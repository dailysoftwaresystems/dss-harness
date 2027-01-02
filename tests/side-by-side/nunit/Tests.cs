using NUnit.Framework;

[assembly: Parallelizable(ParallelScope.Fixtures)]
[assembly: LevelOfParallelism(8)]

namespace SideBySide
{
    public class FreeOne { [Test] public void Runs() => Held.Meets("one", "two"); }
    public class FreeTwo { [Test] public void Runs() => Held.Meets("two", "one"); }

    [NonParallelizable] public class Marked { [Test] public void Runs() => Held.Alone(); }
    [Parallelizable(ParallelScope.None)] public class Scoped { [Test] public void Runs() => Held.Alone(); }

    [NonParallelizable] public abstract class Based { [Test] public void Runs() => Held.Alone(); }

    public class BasedOne : Based;
    public class BasedTwo : Based;

    public class ByMethod { [Test, NonParallelizable] public void Marked() => Held.Alone(); [Test] public void Runs() => Held.Beside(); }
}

namespace SideBySide.Space
{
    [SetUpFixture, NonParallelizable] public class SetsUp { [OneTimeSetUp] public void Up() { } }

    public class InSpaceOne { [Test] public void Runs() => Held.Alone(); }
    public class InSpaceTwo { [Test] public void Runs() => Held.Alone(); }
}
