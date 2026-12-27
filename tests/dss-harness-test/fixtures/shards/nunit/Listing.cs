// What names.txt and platform.json list: NUnit 5.0.0 by NUnit3TestAdapter 6.4.0, through VSTest 18.12.0 (dotnet vstest --ListFullyQualifiedTests)
// and as an application of Microsoft.Testing.Platform 2.5.3 (EnableNUnitRunner; --list-tests json), on .NET 10. platform.trx.txt is the class and the
// method its TRX (--report-trx) names each test by.
using NUnit.Framework;

namespace Ns
{
    public class Plain { [Test] public void One() { } }

    [TestFixture("eu", 2)]
    [TestFixture("a(b", 3)]
    public class Given(string region, int count) { [Test] public void One() => Assert.That(region, Has.Length.GreaterThan(count - count)); }

    [TestFixture(typeof(int))]
    [TestFixture(typeof(List<int>))]
    public class Generic<T> { [Test] public void One() => Assert.That(typeof(T), Is.Not.Null); }

    [TestFixture(typeof(string), typeof(List<int>), "eu", 2)]
    public class Both<T, U>(string region, int count) { [Test] public void One() => Assert.That((typeof(T), typeof(U), region, count), Is.Not.Null); }

    [TestFixture(TestName = "A name of its own")]
    public class Named { [Test] public void One() { } }

    public class Outer
    {
        public class Inner { [Test] public void One() { } }

        [TestFixture("x")]
        public class InnerGiven(string value) { [Test] public void One() => Assert.That(value, Is.Not.Null); }
    }

    [TestFixture(typeof(int))]
    public class OuterOf<T>
    {
        [Test] public void One() => Assert.That(typeof(T), Is.Not.Null);

        [TestFixture(typeof(int), typeof(string))]
        public class InnerOf<U> { [Test] public void One() => Assert.That((typeof(T), typeof(U)), Is.Not.Null); }
    }

    public class Cases
    {
        [TestCase(1, "a.b(c)")]
        [TestCase(2, "x", TestName = "Renamed.case")]
        [TestCase(3, "y", TestName = "Empty.Of")]
        public void Of(int number, string text) => Assert.That(text, Has.Length.GreaterThan(number - number));
    }

    [SetUpFixture]
    public class Around { [OneTimeSetUp] public void Begin() { } }
}

public class InNoNamespace { [Test] public void One() { } }

namespace Ns.More
{
    public enum Kind { Small, Large }

    [TestFixture(1.5)]
    [TestFixture('(')]
    [TestFixture('"')]
    [TestFixture('\'')]
    [TestFixture(") \"quoted\" \\ <.>")]
    [TestFixture("two\nlines")]
    [TestFixture(null)]
    [TestFixture(Kind.Large)]
    [TestFixture(typeof(Kind))]
    [TestFixture(new[] { 1, 2 })]
    [TestFixture("a text of a length that no one would write in a name of a fixture, which goes on")]
    public class Args(object? value) { [Test] public void One() => Assert.That(value, Is.Null.Or.Not.Null); }

    [TestFixture(typeof(int[,]))]
    [TestFixture(typeof(Dictionary<int, string>))]
    [TestFixture(typeof(Outer.Held))]
    [TestFixture(typeof(int?))]
    public class Of<T> { [Test] public void One() => Assert.That(typeof(T), Is.Not.Null); }

    public class Outer
    {
        public class Held { }

        [TestFixture(typeof(int))]
        public class Inner<T> { [Test] public void One() => Assert.That(typeof(T), Is.Not.Null); }
    }

    public class Around<T>
    {
        public class Plain { [Test] public void One() => Assert.That(typeof(T), Is.Not.Null); }

        [TestFixture(typeof(int), typeof(string))]
        public class Both<U> { [Test] public void One() => Assert.That((typeof(T), typeof(U)), Is.Not.Null); }

        [TestFixture(typeof(int))]
        public class Given { [Test] public void One() => Assert.That(typeof(T), Is.Not.Null); }
    }

    public abstract class Base
    {
        [Test] public void Kept() { }

        [TestCase(1, TestName = "A case")]
        [TestCase(2, TestName = "Renamed.kept")]
        [TestCase(3)]
        public void Cased(int number) { }
    }

    public class Built : Base { [Test] public void One() { } }

    [TestFixture("q r")]
    public class BuiltGiven(string text) : Base { public string Text => text; }

    [TestFixtureSource(nameof(Values))]
    public class FromSource(int value)
    {
        private static readonly object[] Values = [1, new TestFixtureData(3).SetArgDisplayNames("three")];
        [Test] public void One() => Assert.That(value, Is.Positive);
        [Test] public void Many([Values(1, 2)] int count, [Values("a", "b.c")] string text) => Assert.That(text, Has.Length.GreaterThan(count - count));
        [TestCase(1.5)] public void Generic<T>(T given) => Assert.That(given, Is.Not.Null);
    }

    [Parallelizable] public class Later { [Theory] public void Held([Values] bool any) => Assert.That(any, Is.True.Or.False); [Test] public async Task Waits() => await Task.Yield(); }
}
