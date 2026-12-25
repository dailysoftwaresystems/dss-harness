using DssHarness.Core.Anchors;

namespace DssHarness.Tests;

/// <summary>
/// Holds the lock on a pair of anchor registries from a thread of its own (<see cref="TestThread"/>), as another process
/// would, until disposed. A failure on that thread - the lock not opening, say - is raised to the test, never left on a
/// thread nothing watches, where it would end the test host.
/// </summary>
internal sealed class RegistryLockHolder : IDisposable
{
    private readonly ManualResetEventSlim _held = new();
    private readonly ManualResetEventSlim _release = new();
    private readonly TestThread _thread;
    private int _failed;

    private RegistryLockHolder(IAnchorRegistryLock registryLock, AnchorRegistries registries)
    {
        _thread = TestThread.Start(() =>
        {
            try
            {
                registryLock.RunExclusiveAsync(
                        registries,
                        () =>
                        {
                            _held.Set();
                            _release.Wait(TimeSpan.FromSeconds(60));
                            return 0;
                        },
                        CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception)
            {
                // Said to the taker at once, which raises the failure itself as it disposes.
                Volatile.Write(ref _failed, 1);
                _held.Set();
                throw;
            }
        });
    }

    /// <summary>Takes the lock on another thread, and returns once it holds it.</summary>
    public static RegistryLockHolder Take(IAnchorRegistryLock registryLock, AnchorRegistries registries, CancellationToken cancellationToken)
    {
        var holder = new RegistryLockHolder(registryLock, registries);

        if (!holder._held.Wait(TimeSpan.FromSeconds(60), cancellationToken) || Volatile.Read(ref holder._failed) == 1)
        {
            holder.Dispose();
            Assert.Fail("The holder never took the lock.");
        }

        return holder;
    }

    /// <summary>Releases the lock, and raises whatever failed on the holder's thread.</summary>
    public void Dispose()
    {
        _release.Set();

        try
        {
            _thread.Join();
        }
        finally
        {
            _held.Dispose();
            _release.Dispose();
        }
    }
}
