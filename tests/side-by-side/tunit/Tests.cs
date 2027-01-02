using TUnit.Core;

namespace SideBySide;

public class FreeOne { [Test] public void Runs() => Held.Meets("one", "two"); }
public class FreeTwo { [Test] public void Runs() => Held.Meets("two", "one"); }

[NotInParallel("db")] public class DbOne { [Test] public void Runs() => Held.Beside("db"); }
[NotInParallel(["db", "net"])] public class DbAndNet { [Test] public void Runs() => Held.Beside("db", "net"); }
[NotInParallel("net")] public class Net { [Test] public void Runs() => Held.Beside("net"); }
[NotInParallel("api")] public class Api { [Test] public void Runs() => Held.Beside("api"); }

[NotInParallel("base")] public abstract class Based { [Test] public void Runs() => Held.Beside("base"); }

[InheritsTests] public class BasedOne : Based;
[InheritsTests] public class BasedTwo : Based;

public class ByMethod { [Test, NotInParallel("api")] public void Marked() => Held.Beside("api"); [Test] public void Runs() => Held.Beside(); }

[NotInParallel] public class AloneOne { [Test] public void Runs() => Held.Alone(); }
[NotInParallel] public class AloneTwo { [Test] public void Runs() => Held.Alone(); }

public class Limit : TUnit.Core.Interfaces.IParallelLimit { int TUnit.Core.Interfaces.IParallelLimit.Limit => 1; }

[ParallelLimiter<Limit>] public class LimitedOne { [Test] public void Runs() => Held.Beside("limit"); }
[ParallelLimiter<Limit>] public class LimitedTwo { [Test] public void Runs() => Held.Beside("limit"); }

[ParallelGroup("group")] public class Grouped { [Test] public void Runs() => Held.Alone(); }
