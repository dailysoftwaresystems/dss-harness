using Xunit;

[assembly: Xunit.v3.Parallelization(MaxThreads = 8)]

namespace SideBySide;

public class FreeOne { [Fact] public void Runs() => Held.Meets("one", "two"); }
public class FreeTwo { [Fact] public void Runs() => Held.Meets("two", "one"); }

[Collection("named")] public class NamedOne { [Fact] public void Runs() => Held.Beside("named"); }
[Collection("named")] public class NamedTwo { [Fact] public void Runs() => Held.Beside("named"); }

public class Kind;

[Collection(typeof(Kind))] public class TypedOne { [Fact] public void Runs() => Held.Beside("typed"); }
[Collection<Kind>] public class TypedTwo { [Fact] public void Runs() => Held.Beside("typed"); }

[Collection("base")] public abstract class Based { [Fact] public void Runs() => Held.Beside("base"); }

public class BasedOne : Based;
public class BasedTwo : Based;

[CollectionDefinition("apart", DisableParallelization = true)] public class Apart;

[Collection("apart")] public class ApartOne { [Fact] public void Runs() => Held.Alone(); }
[Collection("apart")] public class ApartTwo { [Fact] public void Runs() => Held.Alone(); }
