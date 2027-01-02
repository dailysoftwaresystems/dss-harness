using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Workers = 8, Scope = ExecutionScope.ClassLevel)]

namespace SideBySide;

[TestClass] public class FreeOne { [TestMethod] public void Runs() => Held.Meets("one", "two"); }
[TestClass] public class FreeTwo { [TestMethod] public void Runs() => Held.Meets("two", "one"); }

[TestClass, DoNotParallelize] public class MarkedOne { [TestMethod] public void Runs() => Held.Alone(); }
[TestClass, DoNotParallelize] public class MarkedTwo { [TestMethod] public void Runs() => Held.Alone(); }

[DoNotParallelize] public abstract class Based { [TestMethod] public void Runs() => Held.Alone(); }

[TestClass] public class BasedOne : Based;
[TestClass] public class BasedTwo : Based;

[TestClass] public class ByMethod { [TestMethod, DoNotParallelize] public void Marked() => Held.Alone(); [TestMethod] public void Runs() => Held.Beside(); }
